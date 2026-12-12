"""Exercise the distributed portrait worker without using any personal images."""
import argparse,json,os,subprocess,sys
from pathlib import Path
from PIL import Image,ImageDraw

def main():
    p=argparse.ArgumentParser();p.add_argument('--backend',type=Path,required=True);p.add_argument('--output',type=Path,required=True);args=p.parse_args()
    root=args.output.resolve();root.mkdir(parents=True,exist_ok=True);checks=[]
    photo=root/'synthetic-subject.png';image=Image.new('RGB',(400,600),'white');draw=ImageDraw.Draw(image);draw.ellipse((130,40,270,210),fill=(160,100,70));draw.rounded_rectangle((80,200,320,590),radius=50,fill=(25,70,130));image.save(photo)
    webp=root/'synthetic-subject.webp';image.save(webp,'WEBP',lossless=True)
    before=photo.read_bytes()
    def run(name,body):
        folder=root/name;folder.mkdir(exist_ok=True);job=folder/'job.json';job.write_text(json.dumps(body),encoding='utf-8');result=subprocess.run([str(args.backend.resolve()),'--graphics-job',str(job)],timeout=90,capture_output=True,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        value=json.loads((folder/'result.json').read_text(encoding='utf-8'));return result,value
    code,result=run('portrait',{'photo':str(photo),'detect':False,'remove_background':True})
    assert code.returncode==0 and result['ok'],result
    with Image.open(result['preview']) as out:
        assert out.size==(512,512) and out.mode=='RGBA';lo,hi=out.getextrema()[3];assert lo<50 and hi>200
    checks.append('Local alpha matte, manual crop and 512px PNG')
    code,result=run('convert',{'action':'convert','photo':str(webp)})
    assert code.returncode==0 and result['ok'] and Path(result['png']).parent==root and Path(result['png'])!=photo and result.get('deleted_source') is True and not webp.exists(),result
    with Image.open(result['png']) as out:
        assert out.format=='PNG' and out.size==(400,600)
    checks.append('WEBP photo converted to PNG and original WEBP removed')
    code,result=run('no-face',{'photo':str(photo),'detect':True})
    assert code.returncode!=0 and result['ok'] is False,result
    checks.append('Ambiguous or unrecognized face requires manual framing')
    assert before==photo.read_bytes();checks.append('Original image preserved')
    report={'passed':True,'syntheticDataOnly':True,'checks':checks};(root/'graphics-smoke.json').write_text(json.dumps(report,indent=2),encoding='utf-8');print(json.dumps(report))
if __name__=='__main__':main()
